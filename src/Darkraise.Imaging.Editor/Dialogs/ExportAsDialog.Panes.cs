using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Pixels;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Dialogs;

// The options of each format, one pane a view-model.
public static partial class ExportAsDialog
{
    private static readonly ValueFormat OneDecimal = new(Decimals: 1);

    private static readonly PixelDepthOption[] Depths = [PixelDepthOption.Bpc8, PixelDepthOption.Bpc16];

    private static readonly (IcoSizes Size, string Label)[] IconSizes =
    [
        (IcoSizes.S16, "16"),
        (IcoSizes.S24, "24"),
        (IcoSizes.S32, "32"),
        (IcoSizes.S48, "48"),
        (IcoSizes.S64, "64"),
        (IcoSizes.S128, "128"),
        (IcoSizes.S256, "256"),
    ];

    internal static Panel BuildOptionsPaneView(IExportOptionsPane pane) =>
        pane switch
        {
            JpegOptionsViewModel jpeg => Rows(
                NumberField("Quality", ValueFormat.Plain, 1, 100, jpeg.Quality, value => jpeg.Quality = (int)value),
                ChoiceField(
                    "Chroma subsampling",
                    [ChromaSubsampling.Y420, ChromaSubsampling.Y422, ChromaSubsampling.Y444],
                    value => value.ToString(),
                    jpeg.Subsampling,
                    value => jpeg.Subsampling = value
                )
            ),
            PngOptionsViewModel png => Rows(
                DepthField(DepthLabel, png.Depth, value => png.Depth = value),
                AlphaField(png.Alpha, value => png.Alpha = value)
            ),
            TiffOptionsViewModel tiff => Rows(
                ChoiceField(
                    "Compression",
                    [TiffCompression.None, TiffCompression.PackBits, TiffCompression.Lzw, TiffCompression.Zip],
                    CompressionLabel,
                    tiff.Compression,
                    value => tiff.Compression = value
                ),
                DepthField(DepthLabel, tiff.Depth, value => tiff.Depth = value)
            ),
            WebPOptionsViewModel webp => LosslessRows(
                webp.Lossless,
                value => webp.Lossless = value,
                NumberField("Quality", ValueFormat.Plain, 1, 100, webp.Quality, value => webp.Quality = (int)value)
            ),
            GifOptionsViewModel gif => Rows(CheckField("Dither", gif.Dither, value => gif.Dither = value)),
            AvifOptionsViewModel avif => LosslessRows(
                avif.Lossless,
                value => avif.Lossless = value,
                NumberField("Quality", ValueFormat.Plain, 0, 100, avif.Quality, value => avif.Quality = (int)value),
                DepthField(TenBitDepthLabel, avif.Depth, value => avif.Depth = value)
            ),
            HeicOptionsViewModel heic => Rows(
                NumberField("Quality", ValueFormat.Plain, 0, 100, heic.Quality, value => heic.Quality = (int)value),
                DepthField(TenBitDepthLabel, heic.Depth, value => heic.Depth = value)
            ),
            JpegXlOptionsViewModel jxl => LosslessRows(
                jxl.Lossless,
                value => jxl.Lossless = value,
                NumberField("Distance", OneDecimal, 0.1, 19.9, jxl.Distance, value => jxl.Distance = value),
                DepthField(DepthLabel, jxl.Depth, value => jxl.Depth = value)
            ),
            Jpeg2000OptionsViewModel jp2 => LosslessRows(
                jp2.Lossless,
                value => jp2.Lossless = value,
                NumberField("Compression ratio", OneDecimal, 1, 1000, jp2.Ratio, value => jp2.Ratio = value),
                DepthField(DepthLabel, jp2.Depth, value => jp2.Depth = value)
            ),
            BmpOptionsViewModel bmp => Rows(AlphaField(bmp.Alpha, value => bmp.Alpha = value)),
            TgaOptionsViewModel tga => Rows(
                AlphaField(tga.Alpha, value => tga.Alpha = value),
                CheckField("Run-length compression", tga.Rle, value => tga.Rle = value)
            ),
            IcoOptionsViewModel ico => BuildIcoPane(ico),
            PnmOptionsViewModel pnm => Rows(
                DepthField(DepthLabel, pnm.Depth, value => pnm.Depth = value),
                AlphaField(pnm.Alpha, value => pnm.Alpha = value)
            ),
            QoiOptionsViewModel qoi => Rows(AlphaField(qoi.Alpha, value => qoi.Alpha = value)),
            _ => new Panel(),
        };

    internal static string DepthLabel(PixelDepthOption depth) =>
        depth switch
        {
            PixelDepthOption.Bpc8 => "8-bit",
            PixelDepthOption.Bpc16 => "16-bit",
            _ => depth.ToString(),
        };

    // AVIF and HEIC write a deep picture with 10 bits, a lossless AVIF too: it is exact to those 10 bits.
    internal static string TenBitDepthLabel(PixelDepthOption depth) =>
        depth == PixelDepthOption.Bpc16 ? "10-bit" : DepthLabel(depth);

    internal static string CompressionLabel(TiffCompression compression) =>
        compression switch
        {
            TiffCompression.None => "None",
            TiffCompression.Lzw => "LZW",
            TiffCompression.Zip => "ZIP",
            TiffCompression.PackBits => "PackBits",
            _ => compression.ToString(),
        };

    private static Panel BuildIcoPane(IcoOptionsViewModel ico)
    {
        var sizes = new WrapPanel();
        foreach (var (size, label) in IconSizes)
        {
            var box = new CheckBox { Text = label, IsChecked = ico.Sizes.HasFlag(size) };
            box.CheckedChanged += value => ico.Sizes = value ? ico.Sizes | size : ico.Sizes & ~size;
            sizes.Add(box);
        }
        return Rows(new Field { Label = "Sizes", Input = sizes });
    }

    private static Panel Rows(params ReadOnlySpan<Field> fields)
    {
        var panel = new Panel { Layout = new StackLayout(Orientation.Vertical, ThemeManager.Current.SpacingSm) };
        foreach (Field field in fields)
            panel.Add(field);
        return panel;
    }

    // The first field sets how much is lost, which a lossless export has no use for.
    private static Panel LosslessRows(bool lossless, Action<bool> set, Field loss, params ReadOnlySpan<Field> others)
    {
        loss.Input!.Enabled = !lossless;
        Field check = CheckField(
            "Lossless",
            lossless,
            value =>
            {
                set(value);
                loss.Input!.Enabled = !value;
            }
        );
        return Rows([check, loss, .. others]);
    }

    private static Field NumberField(string label, ValueFormat format, double min, double max, double value, Action<double> set)
    {
        var input = new ValueField(format, fill: true)
        {
            ShowStepper = true,
            Min = min,
            Max = max,
            Value = value,
        };
        input.ValueChanged += set;
        return new Field { Label = label, Input = input };
    }

    private static Field ChoiceField<T>(string label, T[] values, Func<T, string> name, T selected, Action<T> set)
    {
        var input = new ComboBox();
        foreach (T value in values)
            input.Items.Add(name(value));
        input.SelectedIndex = Array.IndexOf(values, selected);
        input.SelectionChanged += index =>
        {
            if (index >= 0)
                set(values[index]);
        };
        return new Field { Label = label, Input = input };
    }

    private static Field DepthField(Func<PixelDepthOption, string> name, PixelDepthOption depth, Action<PixelDepthOption> set) =>
        ChoiceField("Depth", Depths, name, depth, set);

    private static Field AlphaField(bool alpha, Action<bool> set) => CheckField("Keep transparency", alpha, set);

    private static Field CheckField(string text, bool value, Action<bool> set)
    {
        var input = new CheckBox { Text = text, IsChecked = value };
        input.CheckedChanged += set;
        return new Field { Input = input };
    }
}
